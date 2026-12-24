require_relative 'base'

module SketchupLink
  module Commands
    # Creates an empty PanelContainer of a project: at the model root, or inside another
    # container of the same project (container_id). It is placed at the origin of its
    # parent; the user then moves it. The project becomes the active project of the model.
    class CreateProjectPanelContainer < Base
      MAX_NAME_LENGTH = 200

      def execute(request)
        require_keys_with_optional(
          request,
          %w[command project_id project_name session_token],
          %w[name container_id]
        )
        authenticate(request)

        project_id = request['project_id']
        project_name = request['project_name']
        name = request['name']
        validate_id!(project_id, 'project id')
        raise ArgumentError, 'project_name must be a string.' unless project_name.nil? || project_name.is_a?(String)
        unless name.nil? || (name.is_a?(String) && name.strip.length.between?(1, MAX_NAME_LENGTH))
          raise ArgumentError, "name must contain 1 through #{MAX_NAME_LENGTH} characters."
        end

        model = Sketchup.active_model
        registry = SketchupLink.object_registry
        parent = nil
        unless request['container_id'].nil?
          parent = container!(request['container_id'], model)
          ensure_project!(parent, project_id, model)
        end

        container = PanelContainer.new(
          id: "panel-container-#{SecureRandom.hex(8)}",
          name: name&.strip,
          project_id: parent ? nil : project_id,
          container_id: parent&.id
        )

        model.start_operation("Create #{container.name}", true)
        begin
          ProjectSync.activate(model, project_id, project_name)
          container.create_sketchup_group(model)
          registry.add(container)
          parent&.register_container(container)
          model.commit_operation
        rescue StandardError
          model.abort_operation
          registry.reload_from_model(model)
          raise
        end

        response('create_project_panel_container', object: ProjectSync.container_snapshot(container, model))
      end
    end
  end
end
