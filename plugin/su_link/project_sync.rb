module SketchupLink
  # Project membership in the model:
  # * The model remembers its active project (model attribute 'project_id'), set by
  #   load_project, save_project and create_project_panel_container.
  # * Every top-level PanelContainer remembers its project (group attribute 'project_id');
  #   nested containers and panels belong to the project of their outermost container.
  #   Top-level containers created in SketchUp without a project belong to the active one.
  # Changes are sent to the server by SyncQueue; tree snapshots (snapshot,
  # container_snapshot) are used by "Save", load_project and the commands that return a
  # container.
  module ProjectSync
    class << self
      def active_project_id(model = Sketchup.active_model)
        model&.get_attribute(DICT_NAME, 'project_id')
      end

      # Makes project_id the active project of the model. Top-level containers without a
      # project are assigned to the previous active project first, so they do not move to
      # the new one. Must be called inside an operation.
      def activate(model, project_id, project_name)
        assign_unassigned_containers(model, active_project_id(model))
        model.set_attribute(DICT_NAME, 'project_id', project_id)
        model.set_attribute(DICT_NAME, 'project_name', project_name) if project_name
        # Objects that follow the active project may now belong to another one.
        SketchupLink.object_registry.ids.each { |id| SyncQueue.changed(id) }
      end

      # Clears the active project of the model when it matches project_id.
      # Must be called inside an operation.
      def deactivate(model, project_id)
        return unless active_project_id(model) == project_id

        model.delete_attribute(DICT_NAME, 'project_id')
        model.delete_attribute(DICT_NAME, 'project_name')
      end

      # Must be called inside an operation.
      def assign_unassigned_containers(model, project_id)
        return unless project_id

        SketchupLink.object_registry.root_containers.each do |container|
          container.assign_project(project_id, model) if container.project_id.nil?
        end
      end

      # The project of a Panel or PanelContainer: the one of its outermost container, or
      # the active project. nil for a panel at the model root (not part of any project).
      def project_of(object, model = Sketchup.active_model)
        root = object.is_a?(PanelContainer) ? object.root_container : object.ancestors.first
        return nil unless root

        root.project_id || active_project_id(model)
      end

      # Raises unless the model already has containers of the project or allow_empty is set:
      # "Save" replaces the project with the model, so an unrelated model would clear it.
      def ensure_project_in_model!(model, project_id, project_name, allow_empty)
        return if allow_empty == true

        active = active_project_id(model)
        present = SketchupLink.object_registry.root_containers.any? do |container|
          container.entity(model) && (container.project_id || active || project_id) == project_id
        end
        return if present

        raise ArgumentError,
              "The SketchUp model has no PanelContainers of project '#{project_name}'. " \
              'Load the project into SketchUp first: otherwise it would be cleared.'
      end

      # A PanelContainer hash with its panels and nested containers (recursively).
      def container_snapshot(container, model = Sketchup.active_model)
        registry = SketchupLink.object_registry
        panels = container.panel_ids.map do |id|
          panel = registry.find(id)
          panel.to_h if panel.is_a?(Panel) && panel.entity(model)
        end.compact
        containers = container.container_ids.map do |id|
          child = registry.find(id)
          container_snapshot(child, model) if child.is_a?(PanelContainer) && child.entity(model)
        end.compact
        container.to_h.merge(panels: panels, containers: containers)
      end

      # project_id => array of top-level container trees. The active project is always
      # present (possibly empty).
      def snapshot(model = Sketchup.active_model)
        active = active_project_id(model)
        projects = {}
        projects[active] = [] if active

        SketchupLink.object_registry.root_containers.each do |container|
          project_id = container.project_id || active
          next unless project_id && container.entity(model)

          (projects[project_id] ||= []) << container_snapshot(container, model)
        end
        projects
      end
    end
  end
end
