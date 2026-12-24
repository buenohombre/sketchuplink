require_relative 'base'

module SketchupLink
  module Commands
    # "Save" in the web UI: makes the project the active project of the model and returns
    # the project's top-level PanelContainers with all their content; the C# server
    # replaces the project with them. Top-level containers without a project go to the
    # previous active project (they were already synced there) or, when the model had no
    # active project, to this one.
    # Unless allow_empty is true, the command refuses (and does not touch the model) when
    # the model has no containers of the project: saving an unrelated model would clear
    # the saved project. Later changes are sent by SyncQueue.
    class SaveProject < Base

      def execute(request)
        require_keys(request, %w[allow_empty command project_id project_name session_token])
        authenticate(request)

        project_id = request['project_id']
        project_name = request['project_name']
        unless project_id.is_a?(String) && project_id.match?(ID_PATTERN)
          raise ArgumentError, "Invalid project id: #{project_id.inspect}."
        end
        raise ArgumentError, 'project_name must be a string.' unless project_name.nil? || project_name.is_a?(String)

        model = Sketchup.active_model
        ProjectSync.ensure_project_in_model!(model, project_id, project_name, request['allow_empty'])
        bind_project(model, project_id, project_name)

        containers = ProjectSync.snapshot(model)[project_id] || []
        response('save_project', project_id: project_id, panel_containers: containers)
      end

      private

      def bind_project(model, project_id, project_name)
        unassigned = SketchupLink.object_registry.root_containers.any? do |container|
          container.project_id.nil? && container.entity(model)
        end
        return if !unassigned && ProjectSync.active_project_id(model) == project_id

        model.start_operation('SketchUp Link: save project', true)
        begin
          ProjectSync.activate(model, project_id, project_name)
          ProjectSync.assign_unassigned_containers(model, project_id)
          model.commit_operation
        rescue StandardError
          model.abort_operation
          raise
        end
      end
    end
  end
end
